using System;
using System.Collections.Generic;
using System.Linq;
using MaxTool.Core.Services;

namespace MaxTool.App.Native;

internal sealed class PresentSamples
{
	internal readonly record struct Reading(int Pid, int Fps, double FrameMs, long Anchor, double? LowFps, int Provider, long Chain);

	private sealed class ProcessTrack
	{
		internal long LastSeen;

		internal bool Generated { get; }

		internal Dictionary<long, FrameSeries> ApiChains { get; }

		internal Dictionary<long, FrameSeries> Chains { get; }

		internal FrameSeries?[] Series { get; }

		public ProcessTrack(bool generated)
		{
			Generated = generated;
			ApiChains = new Dictionary<long, FrameSeries>();
			Chains = new Dictionary<long, FrameSeries>();
			Series = new FrameSeries[4];
		}
	}

	private sealed class FrameSeries
	{
		private readonly long[] _stamps = new long[512];

		private int _next;

		private int _count;

		internal long Anchor { get; private set; }

		internal bool TryAdd(long stamp, long maxGap)
		{
			if (stamp <= Anchor)
			{
				return false;
			}
			if (Anchor != 0L && stamp - Anchor > maxGap)
			{
				_next = (_count = 0);
			}
			_stamps[_next] = stamp;
			_next = (_next + 1) % 512;
			_count = Math.Min(_count + 1, 512);
			Anchor = stamp;
			return true;
		}

		private long At(int age)
		{
			return _stamps[(_next + 512 - 1 - age) % 512];
		}

		internal int CopyUpTo(long anchor, Span<long> destination)
		{
			if (anchor > Anchor || _count > destination.Length)
			{
				return 0;
			}
			int result = 0;
			for (int num = _count - 1; num >= 0; num--)
			{
				long num2 = At(num);
				if (num2 > anchor)
				{
					return 0;
				}
				destination[result++] = num2;
				if (num2 == anchor)
				{
					return result;
				}
			}
			return 0;
		}

		internal bool IsRecent(long now, long maxAge)
		{
			if (_count >= 3 && now >= Anchor)
			{
				return now - Anchor <= maxAge;
			}
			return false;
		}

		internal double? EstimateRate(long units, long fullWindow)
		{
			int num = 0;
			int num2 = 0;
			long num3 = 0L;
			long num4 = 0L;
			for (int i = 1; i < _count; i++)
			{
				long num5 = Anchor - At(i);
				if (num5 > fullWindow)
				{
					break;
				}
				num2 = i;
				num4 = num5;
				if (num5 <= units)
				{
					num = i;
					num3 = num5;
				}
			}
			if (num >= 2)
			{
				return (double)num * (double)units / (double)num3;
			}
			if (num2 < 2)
			{
				return null;
			}
			return (double)num2 * (double)units / (double)num4;
		}

		internal double? SlowestRate(long units, double percent)
		{
			int num = _count - 1;
			if (num < 60)
			{
				return null;
			}
			Span<long> span = stackalloc long[num];
			for (int i = 0; i < num; i++)
			{
				span[i] = At(i) - At(i + 1);
			}
			span.Sort();
			int num2 = Math.Clamp((int)Math.Ceiling((double)num * percent / 100.0), 1, num);
			double num3 = 0.0;
			int num4 = num2;
			int length = span.Length;
			int num5 = length - num4;
			Span<long> span2 = span.Slice(num5, length - num5);
			for (int j = 0; j < span2.Length; j++)
			{
				long num6 = span2[j];
				num3 += (double)num6;
			}
			return Math.Round((double)units * (double)num2 / num3, 1);
		}
	}

	private const int SourceCount = 4;

	private const int TrackLimit = 128;

	private const int HistoryLength = 512;

	private const int MinimumTailIntervals = 60;

	private readonly object _sync = new object();

	private readonly Dictionary<int, ProcessTrack> _tracks = new Dictionary<int, ProcessTrack>();

	private readonly long _unit;

	internal const int MaximumRateWindowMs = 2000;

	private readonly long _window;

	private readonly long _staleAfter;

	private GamePresentAccumulator? _reportSummary;

	private (int Target, long ProcessBirth, int Provider, long Chain) _reportKey;

	private FrameSeries? _reportSeries;

	private static readonly int[] SourcePriority = new int[4] { 0, 1, 3, 2 };

	private static readonly int[] ChainSources = new int[2] { 0, 3 };

	internal int Count
	{
		get
		{
			lock (_sync)
			{
				return _tracks.Count;
			}
		}
	}

	internal PresentSamples(long units)
	{
		if (units <= 0 || units > 1844674407370955161L)
		{
			throw new ArgumentOutOfRangeException("units");
		}
		_unit = units;
		_window = units * 2;
		_staleAfter = _window + units / 2;
	}

	internal void Record(int pid, int source, long stamp, bool generated, long chain = 0L)
	{
		if (pid < 5 || (uint)source >= 4u || stamp <= 0)
		{
			return;
		}
		lock (_sync)
		{
			if (!_tracks.TryGetValue(pid, out ProcessTrack? value) || value.Generated != generated)
			{
				if (value == null && _tracks.Count >= 128)
				{
					_tracks.Remove(OldestTrack());
				}
				value = new ProcessTrack(generated);
				_tracks[pid] = value;
			}
			bool flag = ((source == 0 || source == 3) ? true : false);
			FrameSeries frameSeries;
			if (flag && chain != 0L)
			{
				Dictionary<long, FrameSeries> dictionary = ((source == 0) ? value.Chains : value.ApiChains);
				if (!dictionary.TryGetValue(chain, out var value2))
				{
					if (dictionary.Count >= 8)
					{
						dictionary.Remove(dictionary.MinBy((KeyValuePair<long, FrameSeries> x) => x.Value.Anchor).Key);
					}
					value2 = new FrameSeries();
					dictionary.Add(chain, value2);
				}
				frameSeries = value2;
			}
			else
			{
				ref FrameSeries? reference = ref value.Series[source];
				frameSeries = reference ?? (reference = new FrameSeries());
			}
			if (frameSeries.TryAdd(stamp, _window))
			{
				value.LastSeen = Math.Max(value.LastSeen, stamp);
			}
		}
	}

	internal void BreakGameSummary()
	{
		lock (_sync)
		{
			_reportSummary = null;
			_reportSeries = null;
		}
	}

	internal GamePresentSummary? UpdateGameSummary(long now, int targetPid, long processBirth, Reading reading)
	{
		lock (_sync)
		{
			if (targetPid <= 4 || reading.Pid != targetPid || processBirth <= 0 || !_tracks.TryGetValue(reading.Pid, out ProcessTrack? value) || value.Generated)
			{
				BreakGameSummary();
				return null;
			}
			FrameSeries? frameSeries = ((reading.Chain == 0L) ? value.Series[reading.Provider] : (reading.Provider switch
			{
				0 => value.Chains.GetValueOrDefault(reading.Chain), 
				3 => value.ApiChains.GetValueOrDefault(reading.Chain), 
				_ => null, 
			}));
			FrameSeries? frameSeries2 = frameSeries;
			if (frameSeries2 == null)
			{
				BreakGameSummary();
				return null;
			}
			(int, long, int, long) tuple = (targetPid, processBirth, reading.Provider, reading.Chain);
			if (_reportSummary != null)
			{
				(int, long, int, long) tuple2 = tuple;
				(int, long, int, long) reportKey = _reportKey;
				if (tuple2.Item1 == reportKey.Item1 && tuple2.Item2 == reportKey.Item2 && tuple2.Item3 == reportKey.Item3 && tuple2.Item4 == reportKey.Item4 && frameSeries2 == _reportSeries)
				{
					goto IL_015a;
				}
			}
			_reportSummary = new GamePresentAccumulator(_unit);
			_reportKey = tuple;
			_reportSeries = frameSeries2;
			goto IL_015a;
			IL_015a:
			if (_reportSummary.Anchor == reading.Anchor)
			{
				return _reportSummary.Snapshot();
			}
			Span<long> destination = stackalloc long[512];
			int num = frameSeries2.CopyUpTo(reading.Anchor, destination);
			bool flag = num < 2;
			if (!flag)
			{
				GamePresentAccumulator.Observation observation = _reportSummary.Observe(destination.Slice(0, num), now);
				bool flag2 = ((observation == GamePresentAccumulator.Observation.Rejected || observation == GamePresentAccumulator.Observation.Gap) ? true : false);
				flag = flag2;
			}
			if (flag)
			{
				_reportSummary = new GamePresentAccumulator(_unit);
				if (num > 1)
				{
					_reportSummary.Observe(destination.Slice(0, num), now);
				}
			}
			return _reportSummary.Snapshot();
		}
	}

	internal int[] ActivePids(long now)
	{
		lock (_sync)
		{
			return (from x in _tracks
				where now - x.Value.LastSeen <= _staleAfter
				select x.Key).ToArray();
		}
	}

	private int OldestTrack()
	{
		int result = 0;
		long num = long.MaxValue;
		foreach (KeyValuePair<int, ProcessTrack> track in _tracks)
		{
			if (track.Value.LastSeen < num)
			{
				num = track.Value.LastSeen;
				result = track.Key;
			}
		}
		return result;
	}

	internal Reading? PickGlobal(long now, int previous)
	{
		lock (_sync)
		{
			Reading? reading = Pick(now, previous, generated: false, 1.0, Array.Empty<int>());
			if (reading.HasValue)
			{
				Reading valueOrDefault = reading.GetValueOrDefault();
				if (now - valueOrDefault.Anchor <= _unit && valueOrDefault.Fps >= 5)
				{
					return valueOrDefault;
				}
			}
			Reading? reading2 = null;
			foreach (var (pid, processTrack2) in _tracks)
			{
				if (processTrack2.Generated)
				{
					continue;
				}
				Reading? reading3 = Measure(pid, processTrack2, now);
				if (reading3.HasValue)
				{
					Reading valueOrDefault2 = reading3.GetValueOrDefault();
					if (now - valueOrDefault2.Anchor <= _unit && (!reading2.HasValue || IsPreferred(valueOrDefault2, reading2.Value)))
					{
						reading2 = valueOrDefault2;
					}
				}
			}
			Reading? result;
			if (reading2.HasValue)
			{
				Reading valueOrDefault3 = reading2.GetValueOrDefault();
				result = AddTail(valueOrDefault3, _tracks[valueOrDefault3.Pid], now, 1.0);
			}
			else
			{
				result = null;
			}
			return result;
		}
	}

	internal Reading? Pick(long now, int preferredPid, bool generated, double? tailPercent = null, int[]? allowedChildren = null)
	{
		Reading? result;
		lock (_sync)
		{
			if (!_tracks.TryGetValue(preferredPid, out ProcessTrack? value) || value.Generated != generated)
			{
				goto IL_005d;
			}
			result = Measure(preferredPid, value, now);
			if (!result.HasValue)
			{
				goto IL_005d;
			}
			Reading valueOrDefault = result.GetValueOrDefault();
			result = AddTail(valueOrDefault, value, now, tailPercent);
			goto end_IL_0009;
			IL_005d:
			Reading? reading = null;
			ProcessTrack? track = null;
			foreach (KeyValuePair<int, ProcessTrack> track2 in _tracks)
			{
				if ((allowedChildren != null && !allowedChildren.Contains(track2.Key)) || track2.Value.Generated != generated)
				{
					continue;
				}
				Reading? reading2 = Measure(track2.Key, track2.Value, now);
				if (reading2.HasValue)
				{
					Reading valueOrDefault2 = reading2.GetValueOrDefault();
					if (!reading.HasValue || IsPreferred(valueOrDefault2, reading.Value))
					{
						reading = valueOrDefault2;
						track = track2.Value;
					}
				}
			}
			Reading? obj;
			if (reading.HasValue && track != null)
			{
				Reading valueOrDefault3 = reading.GetValueOrDefault();
				obj = AddTail(valueOrDefault3, track, now, tailPercent);
			}
			else
			{
				obj = null;
			}
			result = obj;
			end_IL_0009:;
		}
		return result;
	}

	private static bool IsPreferred(Reading candidate, Reading current)
	{
		if (candidate.Fps != current.Fps)
		{
			return candidate.Fps > current.Fps;
		}
		if (candidate.Anchor != current.Anchor)
		{
			return candidate.Anchor > current.Anchor;
		}
		return candidate.Pid < current.Pid;
	}

	private Reading? Measure(int pid, ProcessTrack track, long now)
	{
		int[] chainSources = ChainSources;
		foreach (int num in chainSources)
		{
			Dictionary<long, FrameSeries> dictionary = ((num == 0) ? track.Chains : track.ApiChains);
			if (dictionary.Count == 0)
			{
				continue;
			}
			FrameSeries? frameSeries = null;
			double num2 = 0.0;
			foreach (FrameSeries value in dictionary.Values)
			{
				if (!value.IsRecent(now, _staleAfter))
				{
					continue;
				}
				double? num3 = value.EstimateRate(_unit, _window);
				if (num3.HasValue)
				{
					double valueOrDefault = num3.GetValueOrDefault();
					if (frameSeries == null || (now - frameSeries.Anchor > _unit && now - value.Anchor <= _unit) || (now - frameSeries.Anchor > _unit == now - value.Anchor > _unit && valueOrDefault > num2))
					{
						frameSeries = value;
						num2 = valueOrDefault;
					}
				}
			}
			track.Series[num] = frameSeries;
		}
		chainSources = SourcePriority;
		foreach (int num4 in chainSources)
		{
			FrameSeries? series = track.Series[num4];
			if (series != null && series.IsRecent(now, _staleAfter))
			{
				double? num3 = series.EstimateRate(_unit, _window);
				if (num3.HasValue)
				{
					double valueOrDefault2 = num3.GetValueOrDefault();
					int fps = (int)Math.Round(Math.Clamp(valueOrDefault2, 1.0, 500.0));
					double frameMs = Math.Round(1000.0 / Math.Max(1.0, valueOrDefault2), 1);
					long chain = num4 switch
					{
						0 => track.Chains.FirstOrDefault<KeyValuePair<long, FrameSeries>>((KeyValuePair<long, FrameSeries> pair) => pair.Value == series).Key, 
						3 => track.ApiChains.FirstOrDefault<KeyValuePair<long, FrameSeries>>((KeyValuePair<long, FrameSeries> pair) => pair.Value == series).Key, 
						_ => 0L, 
					};
					return new Reading(pid, fps, frameMs, series.Anchor, null, num4, chain);
				}
			}
		}
		return null;
	}

	private Reading AddTail(Reading reading, ProcessTrack track, long now, double? percent)
	{
		if (percent.HasValue)
		{
			double valueOrDefault = percent.GetValueOrDefault();
			if (double.IsFinite(valueOrDefault) && !(valueOrDefault <= 0.0) && !(valueOrDefault > 100.0))
			{
				int[] sourcePriority = SourcePriority;
				foreach (int num in sourcePriority)
				{
					FrameSeries? frameSeries = track.Series[num];
					if (frameSeries != null && frameSeries.IsRecent(now, _staleAfter) && frameSeries.EstimateRate(_unit, _window).HasValue)
					{
						return reading with
						{
							LowFps = frameSeries.SlowestRate(_unit, valueOrDefault)
						};
					}
				}
				return reading;
			}
		}
		return reading;
	}
}
