using System;

namespace MaxTool.Core.Services;

public sealed class FanThermalProtectionController
{
	private DateTime _aboveThresholdSinceUtc = DateTime.MinValue;

	private bool _protectionLatched;

	public bool IsLatched => _protectionLatched;

	public void Reset()
	{
		_aboveThresholdSinceUtc = DateTime.MinValue;
		_protectionLatched = false;
	}

	public ThermalProtectionResult Evaluate(DateTime nowUtc, int tempC, int baseTargetPct)
	{
		int targetPct = Math.Clamp(baseTargetPct, 0, 100);
		if (tempC >= 100)
		{
			_protectionLatched = true;
			_aboveThresholdSinceUtc = nowUtc;
			return new ThermalProtectionResult(100, ProtectionActive: true, BypassSmoothing: true);
		}
		if (_protectionLatched)
		{
			int num = 94;
			if (tempC <= num)
			{
				_protectionLatched = false;
				_aboveThresholdSinceUtc = DateTime.MinValue;
				return new ThermalProtectionResult(targetPct, ProtectionActive: false, BypassSmoothing: false);
			}
			return new ThermalProtectionResult(100, ProtectionActive: true, BypassSmoothing: true);
		}
		if (tempC >= 98)
		{
			if (_aboveThresholdSinceUtc == DateTime.MinValue)
			{
				_aboveThresholdSinceUtc = nowUtc;
			}
			if (Math.Max(0.0, (nowUtc - _aboveThresholdSinceUtc).TotalSeconds) >= 2.5)
			{
				_protectionLatched = true;
				return new ThermalProtectionResult(100, ProtectionActive: true, BypassSmoothing: true);
			}
			return new ThermalProtectionResult(targetPct, ProtectionActive: false, BypassSmoothing: false);
		}
		_aboveThresholdSinceUtc = DateTime.MinValue;
		return new ThermalProtectionResult(targetPct, ProtectionActive: false, BypassSmoothing: false);
	}
}
