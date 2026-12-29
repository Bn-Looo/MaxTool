using System;

namespace MaxTool.Core.Services;

public sealed class ThrottledProgress : IProgress<double>
{
	private readonly record struct Snapshot(bool HasValue, double Percent, long TimestampMs);

	private readonly Action<double> _sink;

	private readonly double _percentStep;

	private readonly long _intervalMs;

	private readonly Func<long> _clock;

	private readonly object _sync = new object();

	private Snapshot _snapshot;

	public ThrottledProgress(Action<double> onReport, double minDeltaPercent = 1.0, long minIntervalMs = 120L, Func<long>? clockMs = null)
	{
		_sink = onReport ?? throw new ArgumentNullException("onReport");
		_percentStep = ((minDeltaPercent > 0.0) ? minDeltaPercent : 1.0);
		_intervalMs = ((minIntervalMs >= 0) ? minIntervalMs : 120);
		_clock = clockMs ?? ((Func<long>)(() => Environment.TickCount64));
	}

	public void Report(double value)
	{
		if (!double.IsFinite(value))
		{
			return;
		}
		double num = Math.Clamp(value, 0.0, 100.0);
		bool flag;
		lock (_sync)
		{
			long num2 = _clock();
			flag = ShouldPublish(_snapshot, num, num2);
			if (flag)
			{
				_snapshot = new Snapshot(HasValue: true, num, num2);
			}
		}
		if (flag)
		{
			_sink(num);
		}
	}

	private bool ShouldPublish(Snapshot previous, double percent, long now)
	{
		if (!previous.HasValue)
		{
			return true;
		}
		double num = Math.Abs(percent - previous.Percent);
		if ((percent <= 0.0 || percent >= 100.0) && num > 0.0001)
		{
			return true;
		}
		if (!(num >= _percentStep))
		{
			return now - previous.TimestampMs >= _intervalMs;
		}
		return true;
	}
}
