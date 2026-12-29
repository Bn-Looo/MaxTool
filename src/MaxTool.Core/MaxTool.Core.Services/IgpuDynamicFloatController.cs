using System;

namespace MaxTool.Core.Services;

public sealed class IgpuDynamicFloatController
{
	private const double HighLoadThresholdPct = 82.0;

	private const double LowLoadThresholdPct = 52.0;

	private const int StepUpMhz = 100;

	private const int StepDownMhz = 100;

	private static readonly TimeSpan MinAdjustInterval = TimeSpan.FromMilliseconds(1500.0);

	private int _currentTargetMhz;

	private int _consecutiveLowSamples;

	private DateTime _lastAdjustUtc = DateTime.MinValue;

	public int CurrentTargetMhz => _currentTargetMhz;

	public void Reset(int initialMhz = 0)
	{
		_currentTargetMhz = ((initialMhz > 0) ? initialMhz : 0);
		_consecutiveLowSamples = 0;
		_lastAdjustUtc = DateTime.MinValue;
	}

	public (bool ShouldApply, int TargetMhz) Evaluate(DateTime nowUtc, double gpuUsagePct, int minMhz, int maxMhz, int currentObservedMhz = 0)
	{
		int num = Math.Clamp(minMhz, 300, 3200);
		int num2 = Math.Clamp(Math.Max(num, maxMhz), 300, 3200);
		if (_currentTargetMhz <= 0)
		{
			int value = ((currentObservedMhz >= num && currentObservedMhz <= num2) ? ((int)Math.Round((double)currentObservedMhz / 50.0) * 50) : ((num + num2) / 2 / 50 * 50));
			_currentTargetMhz = Math.Clamp(value, num, num2);
			_lastAdjustUtc = nowUtc;
			return (ShouldApply: true, TargetMhz: _currentTargetMhz);
		}
		if (_currentTargetMhz < num || _currentTargetMhz > num2)
		{
			_currentTargetMhz = Math.Clamp(_currentTargetMhz, num, num2);
			_lastAdjustUtc = nowUtc;
			return (ShouldApply: true, TargetMhz: _currentTargetMhz);
		}
		if (nowUtc - _lastAdjustUtc < MinAdjustInterval)
		{
			return (ShouldApply: false, TargetMhz: _currentTargetMhz);
		}
		int num3 = _currentTargetMhz;
		if (gpuUsagePct >= 82.0)
		{
			_consecutiveLowSamples = 0;
			num3 = Math.Min(num2, _currentTargetMhz + 100);
		}
		else if (gpuUsagePct <= 52.0)
		{
			_consecutiveLowSamples++;
			if (_consecutiveLowSamples >= 2)
			{
				num3 = Math.Max(num, _currentTargetMhz - 100);
				_consecutiveLowSamples = 0;
			}
		}
		else
		{
			_consecutiveLowSamples = 0;
		}
		if (num3 != _currentTargetMhz)
		{
			_currentTargetMhz = num3;
			_lastAdjustUtc = nowUtc;
			return (ShouldApply: true, TargetMhz: _currentTargetMhz);
		}
		return (ShouldApply: false, TargetMhz: _currentTargetMhz);
	}
}
