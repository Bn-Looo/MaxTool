using System;

namespace MaxTool.Core.Services;

public sealed class BatteryEtaEstimator
{
	private const double MinValidWatts = 0.5;

	private const double MinValidRemainingWh = 0.2;

	private const double MinValidFullWh = 0.5;

	private const double BasePowerTauSeconds = 75.0;

	private const double FastPowerTauSeconds = 30.0;

	private const double FastPowerChangeRatio = 0.6;

	private const double DisplayTauSeconds = 75.0;

	private const double DisplayFastTauSeconds = 30.0;

	private const double DisplayFastChangeRatio = 0.4;

	private const double LowBatteryMinutes = 30.0;

	private const int MaxMinutes = 2400;

	private const int PowerWindowSize = 15;

	private readonly double[] _powerWindow = new double[15];

	private readonly double[] _powerSortBuffer = new double[15];

	private int _powerWindowCount;

	private int _powerWindowIndex;

	private double _smoothedWatts;

	private bool _hasSmoothedWatts;

	private DateTime _lastSampleUtc = DateTime.MinValue;

	private double _shownMinutes = -1.0;

	public BatteryEtaSnapshot Update(in BatteryEtaInputs input, DateTime utcNow)
	{
		double num = 0.0;
		if (_lastSampleUtc != DateTime.MinValue)
		{
			double totalSeconds = (utcNow - _lastSampleUtc).TotalSeconds;
			num = ((totalSeconds > 120.0) ? 0.0 : Math.Clamp(totalSeconds, 0.0, 120.0));
		}
		_lastSampleUtc = utcNow;
		string text = (input.PowerRuntimeMode ?? string.Empty).Trim().ToLowerInvariant();
		if (!input.HasBattery || text == "no_battery")
		{
			Reset();
			return BatteryEtaSnapshot.None;
		}
		bool flag = input.IsBatteryDischarging || text == "ac_discharging";
		if (input.IsCharging || (input.IsAcOnline && !flag))
		{
			FeedWatts(input.SystemDrawWatts, num);
			_shownMinutes = -1.0;
			return BatteryEtaSnapshot.None;
		}
		double num2 = input.DischargeWatts;
		if (num2 <= 0.5)
		{
			num2 = input.SystemDrawWatts;
		}
		FeedWatts(num2, num);
		double watts = Math.Max(_smoothedWatts, 0.5);
		if (!TryComputeMinutes(in input, watts, out var minutes, out var source))
		{
			_shownMinutes = -1.0;
			return BatteryEtaSnapshot.None;
		}
		minutes = Math.Clamp(minutes, 1.0, 2400.0);
		double num3;
		if (_shownMinutes <= 0.0)
		{
			num3 = minutes;
		}
		else
		{
			num3 = _shownMinutes;
			double num4 = minutes - num3;
			if (minutes <= 30.0)
			{
				num3 = minutes;
			}
			else
			{
				double num5 = ((Math.Abs(num4) / Math.Max(num3, 1.0) > 0.4) ? 30.0 : 75.0);
				double num6 = ((num <= 0.0) ? 1.0 : (1.0 - Math.Exp((0.0 - num) / num5)));
				num3 += num4 * num6;
			}
		}
		_shownMinutes = num3;
		return new BatteryEtaSnapshot(Quantize(num3), source);
	}

	private void FeedWatts(double rawWatts, double dtSeconds)
	{
		if (rawWatts <= 0.0)
		{
			return;
		}
		PushPowerSample(rawWatts);
		double num = MedianPowerSample();
		if (!(num <= 0.5))
		{
			if (!_hasSmoothedWatts || _smoothedWatts <= 0.5 || dtSeconds <= 0.0)
			{
				_smoothedWatts = num;
				_hasSmoothedWatts = true;
			}
			else
			{
				double num2 = ((Math.Abs(num - _smoothedWatts) / Math.Max(_smoothedWatts, 0.5) > 0.6) ? 30.0 : 75.0);
				double num3 = 1.0 - Math.Exp((0.0 - dtSeconds) / num2);
				_smoothedWatts += (num - _smoothedWatts) * num3;
			}
		}
	}

	private void PushPowerSample(double value)
	{
		_powerWindow[_powerWindowIndex] = value;
		_powerWindowIndex = (_powerWindowIndex + 1) % 15;
		if (_powerWindowCount < 15)
		{
			_powerWindowCount++;
		}
	}

	private double MedianPowerSample()
	{
		if (_powerWindowCount <= 0)
		{
			return 0.0;
		}
		Array.Copy(_powerWindow, _powerSortBuffer, _powerWindowCount);
		Array.Sort(_powerSortBuffer, 0, _powerWindowCount);
		int num = _powerWindowCount / 2;
		if (((uint)_powerWindowCount & (true ? 1u : 0u)) != 0)
		{
			return _powerSortBuffer[num];
		}
		return (_powerSortBuffer[num - 1] + _powerSortBuffer[num]) / 2.0;
	}

	private static bool TryComputeMinutes(in BatteryEtaInputs input, double watts, out double minutes, out BatteryEtaSource source)
	{
		minutes = 0.0;
		source = BatteryEtaSource.None;
		double num = Math.Clamp(input.BatteryPercent, 0, 100);
		bool flag = num >= 99.0;
		if (input.RemainingWh > 0.2)
		{
			double num2 = input.RemainingWh;
			if (flag && input.FullWh > 0.5 && num2 < input.FullWh * 0.95)
			{
				num2 = input.FullWh;
				source = BatteryEtaSource.FullCapacity;
			}
			else
			{
				source = BatteryEtaSource.RemainingCapacity;
			}
			minutes = num2 / watts * 60.0;
		}
		else if (input.FullWh > 0.5)
		{
			minutes = input.FullWh * Math.Clamp(num / 100.0, 0.02, 1.0) / watts * 60.0;
			source = BatteryEtaSource.FullCapacity;
		}
		else
		{
			if (input.DriverEtaSeconds <= 0)
			{
				return false;
			}
			minutes = (double)input.DriverEtaSeconds / 60.0;
			source = BatteryEtaSource.DriverReport;
		}
		if (minutes < 1.0)
		{
			if (input.FullWh > 0.5)
			{
				minutes = input.FullWh * Math.Clamp(num / 100.0, 0.02, 1.0) / watts * 60.0;
				source = BatteryEtaSource.FullCapacity;
			}
			if (minutes < 1.0)
			{
				minutes = 1.0;
			}
		}
		if (minutes > 2400.0)
		{
			minutes = 2400.0;
		}
		return true;
	}

	private static int Quantize(double minutes)
	{
		double num = ((minutes >= 120.0) ? 10.0 : ((minutes >= 60.0) ? 5.0 : 1.0));
		double a = Math.Round(minutes / num) * num;
		return Math.Max(1, (int)Math.Round(a));
	}

	private void Reset()
	{
		_powerWindowCount = 0;
		_powerWindowIndex = 0;
		_smoothedWatts = 0.0;
		_hasSmoothedWatts = false;
		_shownMinutes = -1.0;
	}
}
