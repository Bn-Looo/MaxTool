using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

namespace MaxTool.Core.Services;

public sealed class PowerTestSamples
{
	[CompilerGenerated]
	private int _003ClimitWatts_003EP;

	private readonly List<(double Fps, double Watts)> _samples;

	private readonly List<double> _lows;

	private int? _peakTemp;

	private readonly HashSet<long> _seen;

	public int Count => _samples.Count;

	public PowerTestSamples(int limitWatts)
	{
		_003ClimitWatts_003EP = limitWatts;
		_samples = new List<(double, double)>();
		_lows = new List<double>();
		_seen = new HashSet<long>();
	}

	public bool Add(long stamp, bool valid, int ageMs, double fps, double watts, double? lowFps = null, int? temp = null)
	{
		bool flag = !valid || stamp <= 0;
		if (!flag)
		{
			flag = ((ageMs < 0 || ageMs > 2500) ? true : false);
		}
		if (flag || !double.IsFinite(fps) || fps <= 1.0 || !double.IsFinite(watts) || watts <= 0.0 || !_seen.Add(stamp))
		{
			return false;
		}
		_samples.Add((fps, watts));
		if (lowFps.HasValue && lowFps.GetValueOrDefault() > 0.0 && double.IsFinite(lowFps.Value) && lowFps <= fps)
		{
			_lows.Add(lowFps.Value);
		}
		if (temp.HasValue)
		{
			int valueOrDefault = temp.GetValueOrDefault();
			if (valueOrDefault > 0 && valueOrDefault < 150)
			{
				_peakTemp = Math.Max(_peakTemp.GetValueOrDefault(), temp.Value);
			}
		}
		return true;
	}

	public PowerTestSummary? Summarize()
	{
		if (_samples.Count < 8)
		{
			return null;
		}
		double fps = Median(_samples.Select(((double Fps, double Watts) p) => p.Fps));
		double watts = Median(_samples.Select(((double Fps, double Watts) p) => p.Watts));
		double num = Median(_samples.Select(((double Fps, double Watts) p) => Math.Abs(p.Fps - fps)));
		double num2 = Median(_samples.Select(((double Fps, double Watts) p) => Math.Abs(p.Watts - watts)));
		if (num > fps * 0.15 || num2 > watts * 0.25)
		{
			return null;
		}
		double? lowFps = ((_lows.Count >= 8 && _lows.Count * 4 >= _samples.Count * 3) ? new double?(Median(_lows)) : null);
		if (lowFps.HasValue)
		{
			double mid = lowFps.GetValueOrDefault();
			if (Median(_lows.Select((double v) => Math.Abs(v - mid))) > mid * 0.15)
			{
				lowFps = null;
			}
		}
		return new PowerTestSummary(_003ClimitWatts_003EP, _samples.Count, fps, watts, fps / watts, lowFps, _peakTemp);
	}

	private static double Median(IEnumerable<double> values)
	{
		double[] array = values.Order().ToArray();
		int num = array.Length / 2;
		if ((array.Length & 1) != 1)
		{
			return (array[num - 1] + array[num]) / 2.0;
		}
		return array[num];
	}

	public static int? ResolveRecordedLimit(int low, int high, double? sustainedWatts, bool fresh)
	{
		if (fresh && high > low && sustainedWatts.HasValue)
		{
			double valueOrDefault = sustainedWatts.GetValueOrDefault();
			if (double.IsFinite(valueOrDefault))
			{
				bool flag = Math.Abs(valueOrDefault - (double)low) <= 0.5;
				bool flag2 = Math.Abs(valueOrDefault - (double)high) <= 0.5;
				if (flag != flag2)
				{
					return flag ? low : high;
				}
				return null;
			}
		}
		return null;
	}

	public static int? ForGoal(PowerTestSummary? low, PowerTestSummary? high, int goal)
	{
		bool flag = (object?)low == null || (object?)high == null || low.LimitWatts >= high.LimitWatts;
		if (!flag)
		{
			flag = ((goal < 10 || goal > 360) ? true : false);
		}
		if (flag || low == null || high == null)
		{
			return null;
		}
		double? lowFps = low.LowFps;
		if (lowFps.HasValue && lowFps.GetValueOrDefault() > 0.0)
		{
			lowFps = high.LowFps;
			if (lowFps.HasValue && lowFps.GetValueOrDefault() > 0.0)
			{
				if (!Meets(high))
				{
					return null;
				}
				if (!Meets(low))
				{
					return high.LimitWatts;
				}
				if (!(low.ApuWatts < high.ApuWatts * 0.97))
				{
					return null;
				}
				return low.LimitWatts;
			}
		}
		return null;
		bool Meets(PowerTestSummary t)
		{
			if (t.Samples >= 8 && t.Fps >= (double)goal && t.LowFps >= (double)goal * 0.8 && t.ApuWatts > 0.0)
			{
				int? peakTempC = t.PeakTempC;
				if (peakTempC.HasValue)
				{
					int valueOrDefault = peakTempC.GetValueOrDefault();
					if (valueOrDefault > 0)
					{
						return valueOrDefault < 85;
					}
				}
				return false;
			}
			return false;
		}
	}

	public static int? Recommend(PowerTestSummary? first, PowerTestSummary? second)
	{
		if ((object?)first == null || (object?)second == null || first.LimitWatts == second.LimitWatts)
		{
			return null;
		}
		PowerTestSummary powerTestSummary = ((first.LimitWatts < second.LimitWatts) ? first : second);
		PowerTestSummary powerTestSummary2 = ((powerTestSummary == first) ? second : first);
		double? lowFps = powerTestSummary.LowFps;
		if (lowFps.HasValue && lowFps.GetValueOrDefault() > 0.0)
		{
			lowFps = powerTestSummary2.LowFps;
			if (lowFps.HasValue && lowFps.GetValueOrDefault() > 0.0)
			{
				if (powerTestSummary.LowFps >= powerTestSummary2.LowFps * 0.97 && ((powerTestSummary.Fps >= powerTestSummary2.Fps * 0.97 && powerTestSummary.ApuWatts < powerTestSummary2.ApuWatts) || powerTestSummary.FpsPerWatt > powerTestSummary2.FpsPerWatt * 1.03))
				{
					return powerTestSummary.LimitWatts;
				}
				if (powerTestSummary2.LowFps >= powerTestSummary.LowFps * 0.97 && powerTestSummary2.FpsPerWatt > powerTestSummary.FpsPerWatt * 1.03)
				{
					return powerTestSummary2.LimitWatts;
				}
				return null;
			}
		}
		return null;
	}
}
