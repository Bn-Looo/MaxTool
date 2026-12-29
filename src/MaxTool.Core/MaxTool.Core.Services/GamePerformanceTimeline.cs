using System;
using System.Collections.Generic;

namespace MaxTool.Core.Services;

public sealed class GamePerformanceTimeline
{
	private struct Metric
	{
		public long Count;

		private double _sum;

		private double _min;

		private double _max;

		public void Add(double? reading, double max)
		{
			if (!reading.HasValue)
			{
				return;
			}
			double valueOrDefault = reading.GetValueOrDefault();
			if (double.IsFinite(valueOrDefault) && !(valueOrDefault <= 0.0) && !(valueOrDefault > max))
			{
				_sum += valueOrDefault;
				if (Count++ == 0L)
				{
					_min = (_max = valueOrDefault);
					return;
				}
				_min = Math.Min(_min, valueOrDefault);
				_max = Math.Max(_max, valueOrDefault);
			}
		}

		public void Merge(Metric from)
		{
			if (from.Count != 0L)
			{
				if (Count == 0L)
				{
					this = from;
					return;
				}
				Count += from.Count;
				_sum += from._sum;
				_min = Math.Min(_min, from._min);
				_max = Math.Max(_max, from._max);
			}
		}

		public GamePerformanceMetric? Render()
		{
			if (Count != 0L)
			{
				return new GamePerformanceMetric(Count, Math.Round(_sum / (double)Count, 1), Math.Round(_min, 1), Math.Round(_max, 1));
			}
			return null;
		}
	}

	private struct Bucket
	{
		public Metric Etw;

		public Metric Rtss;

		public Metric Apu;

		public Metric Cpu;

		public Metric Amd;

		public Metric NvidiaTemp;

		public Metric NvidiaPower;

		public readonly bool HasEvidence => Etw.Count + Rtss.Count + Apu.Count + Cpu.Count + Amd.Count + NvidiaTemp.Count + NvidiaPower.Count > 0;

		public void Merge(Bucket from)
		{
			Etw.Merge(from.Etw);
			Rtss.Merge(from.Rtss);
			Apu.Merge(from.Apu);
			Cpu.Merge(from.Cpu);
			Amd.Merge(from.Amd);
			NvidiaTemp.Merge(from.NvidiaTemp);
			NvidiaPower.Merge(from.NvidiaPower);
		}

		public GamePerformanceBucket Render(int offset)
		{
			return new GamePerformanceBucket(offset, Etw.Render(), Rtss.Render(), Apu.Render(), Cpu.Render(), Amd.Render(), NvidiaTemp.Render(), NvidiaPower.Render());
		}
	}

	public const int Capacity = 60;

	public const int InitialBucketSeconds = 30;

	private readonly Bucket[] _buckets = new Bucket[60];

	private int _last = -1;

	public int BucketSeconds { get; private set; } = 30;


	public bool HasEvidence => _last >= 0;

	public void Observe(int elapsedSeconds, string? fpsSource, int? fps, GamePerformanceSensors sensors)
	{
		if (elapsedSeconds < 0)
		{
			return;
		}
		Bucket from = default(Bucket);
		if (fpsSource == "etw")
		{
			from.Etw.Add(fps, 10000.0);
		}
		else if (fpsSource == "rtss")
		{
			from.Rtss.Add(fps, 10000.0);
		}
		from.Apu.Add(sensors.ApuWatts, 800.0);
		from.Cpu.Add(sensors.CpuTempC, 150.0);
		from.Amd.Add(sensors.AmdGpuTempC, 150.0);
		from.NvidiaTemp.Add(sensors.NvidiaGpuTempC, 150.0);
		from.NvidiaPower.Add(sensors.NvidiaGpuWatts, 1500.0);
		if (!from.HasEvidence)
		{
			return;
		}
		while (elapsedSeconds / BucketSeconds >= 60)
		{
			for (int i = 0; i < 30; i++)
			{
				_buckets[i] = _buckets[i * 2];
				_buckets[i].Merge(_buckets[i * 2 + 1]);
			}
			Array.Clear(_buckets, 30, 30);
			_last /= 2;
			BucketSeconds *= 2;
		}
		int num = elapsedSeconds / BucketSeconds;
		_buckets[num].Merge(from);
		_last = Math.Max(num, _last);
	}

	public GamePerformanceBucket[] Snapshot()
	{
		List<GamePerformanceBucket> list = new List<GamePerformanceBucket>(_last + 1);
		for (int i = 0; i <= _last; i++)
		{
			if (_buckets[i].HasEvidence)
			{
				list.Add(_buckets[i].Render(i * BucketSeconds));
			}
		}
		return list.ToArray();
	}
}
