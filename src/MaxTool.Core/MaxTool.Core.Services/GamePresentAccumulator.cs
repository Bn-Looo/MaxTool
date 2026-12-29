using System;
using System.Runtime.CompilerServices;

namespace MaxTool.Core.Services;

public sealed class GamePresentAccumulator
{
	public enum Observation
	{
		Rejected,
		Seed,
		Duplicate,
		Recorded,
		Gap
	}

	[CompilerGenerated]
	private long _003CticksPerSecond_003EP;

	public const int WindowLimit = 512;

	public const int MinimumIntervals = 100;

	public const int MinimumPublishSeconds = 3;

	private const int Buckets = 2300;

	private const double FastestSeconds = 5E-05;

	private static readonly double LogStep = Math.Log(1.005);

	private readonly int[] _counts;

	private readonly double[] _seconds;

	private long _lastPublication;

	private double _totalSeconds;

	private long _framesAtLeast50Ms;

	private long _framesAtLeast100Ms;

	public Guid SegmentId { get; }

	public long Anchor { get; private set; }

	public long Count { get; private set; }

	public GamePresentSummary? Published { get; private set; }

	public GamePresentAccumulator(long ticksPerSecond)
	{
		_003CticksPerSecond_003EP = ticksPerSecond;
		_counts = new int[2300];
		_seconds = new double[2300];
		SegmentId = Guid.NewGuid();
	}

	public GamePresentSummary Snapshot()
	{
		return Published ?? new GamePresentSummary(SegmentId, 0L, null, null);
	}

	public static bool CoversObservationStart(long startedTick, long sampleEndTick, int maximumWindowMs)
	{
		if (startedTick >= 0 && sampleEndTick >= startedTick && maximumWindowMs > 0)
		{
			return sampleEndTick - startedTick >= maximumWindowMs;
		}
		return false;
	}

	public static bool CanUseOpeningSegment(long processBirthUtcTicks, long recordingOptInUtcTicks)
	{
		if (recordingOptInUtcTicks > 0 && processBirthUtcTicks > recordingOptInUtcTicks)
		{
			return processBirthUtcTicks - recordingOptInUtcTicks >= 10000000;
		}
		return false;
	}

	public static bool PrimaryReadingMatches(int targetPid, int rendererPid, long processBirthUtcTicks, long currentUtcTicks, int sampleAgeMs)
	{
		bool flag = targetPid <= 4 || targetPid != rendererPid || processBirthUtcTicks <= 0 || currentUtcTicks < processBirthUtcTicks;
		if (!flag)
		{
			flag = ((sampleAgeMs < 0 || sampleAgeMs > 2500) ? true : false);
		}
		if (flag)
		{
			return false;
		}
		return (double)(currentUtcTicks - processBirthUtcTicks) / 10000.0 >= (double)(sampleAgeMs + 100);
	}

	public static bool PrimaryWindowMatches(int targetPid, int rendererPid, long processBirthUtcTicks, long currentUtcTicks, int sampleAgeMs, int maximumWindowMs)
	{
		if (maximumWindowMs <= 0 || !PrimaryReadingMatches(targetPid, rendererPid, processBirthUtcTicks, currentUtcTicks, sampleAgeMs))
		{
			return false;
		}
		return (double)(currentUtcTicks - processBirthUtcTicks) / 10000.0 >= (double)((long)sampleAgeMs + (long)maximumWindowMs + 100);
	}

	public Observation Observe(ReadOnlySpan<long> stamps, long now)
	{
		bool flag = _003CticksPerSecond_003EP <= 0;
		if (!flag)
		{
			int length = stamps.Length;
			flag = ((length < 2 || length > 512) ? true : false);
		}
		if (!flag && stamps[0] > 0 && now >= stamps[stamps.Length - 1])
		{
			for (int i = 1; i < stamps.Length; i++)
			{
				if (stamps[i] <= stamps[i - 1] || (double)(stamps[i] - stamps[i - 1]) / (double)_003CticksPerSecond_003EP > 2.0)
				{
					return Observation.Rejected;
				}
			}
			if (Anchor == 0L)
			{
				Anchor = stamps[stamps.Length - 1];
				_lastPublication = now;
				return Observation.Seed;
			}
			if (stamps[stamps.Length - 1] <= Anchor)
			{
				return Observation.Duplicate;
			}
			int num = stamps.BinarySearch(Anchor);
			if (num < 0)
			{
				return Observation.Gap;
			}
			for (int j = num + 1; j < stamps.Length; j++)
			{
				double num2 = (double)(stamps[j] - stamps[j - 1]) / (double)_003CticksPerSecond_003EP;
				int num3 = Math.Clamp((int)Math.Floor(Math.Log(num2 / 5E-05) / LogStep), 0, 2299);
				_counts[num3]++;
				_seconds[num3] += num2;
				_totalSeconds += num2;
				if (num2 >= 0.05)
				{
					_framesAtLeast50Ms++;
				}
				if (num2 >= 0.1)
				{
					_framesAtLeast100Ms++;
				}
				Count++;
			}
			Anchor = stamps[stamps.Length - 1];
			if (Count - (Published?.IntervalCount ?? 0) >= 100 && (double)(now - _lastPublication) / (double)_003CticksPerSecond_003EP >= 3.0)
			{
				long num4 = (Count + 99) / 100;
				long num5 = num4;
				double num6 = 0.0;
				int num7 = 2299;
				while (num7 >= 0 && num5 > 0)
				{
					int num8 = _counts[num7];
					if (num8 > 0)
					{
						long num9 = Math.Min(num5, num8);
						num6 += _seconds[num7] * (double)num9 / (double)num8;
						num5 -= num9;
					}
					num7--;
				}
				if (num5 == 0L && num6 > 0.0 && _totalSeconds > 0.0)
				{
					Published = new GamePresentSummary(SegmentId, Count, Math.Round((double)Count / _totalSeconds, 1), Math.Round((double)num4 / num6, 1), _framesAtLeast50Ms, _framesAtLeast100Ms);
					_lastPublication = now;
				}
			}
			return Observation.Recorded;
		}
		return Observation.Rejected;
	}
}
