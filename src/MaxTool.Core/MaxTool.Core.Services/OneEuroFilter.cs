using System;

namespace MaxTool.Core.Services;

public sealed class OneEuroFilter
{
	private bool _initialized;

	private double _prevValue;

	private double _prevDerivative;

	public double MinCutoff { get; set; }

	public double Beta { get; set; }

	public double DCutoff { get; set; }

	public OneEuroFilter(double minCutoff = 0.07, double beta = 0.07, double dCutoff = 1.0)
	{
		MinCutoff = Math.Clamp(minCutoff, 0.01, 10.0);
		Beta = Math.Clamp(beta, 0.0, 10.0);
		DCutoff = Math.Clamp(dCutoff, 0.1, 10.0);
	}

	public void Reset()
	{
		_initialized = false;
		_prevValue = 0.0;
		_prevDerivative = 0.0;
	}

	public double Filter(double value, double dtSeconds)
	{
		if (!double.IsFinite(value))
		{
			return _prevValue;
		}
		double num = (double.IsFinite(dtSeconds) ? Math.Clamp(dtSeconds, 0.001, 0.1) : 0.01);
		if (!_initialized)
		{
			_initialized = true;
			_prevValue = value;
			_prevDerivative = 0.0;
			return value;
		}
		double num2 = 1.0 / num;
		double num3 = (value - _prevValue) * num2;
		double num4 = ComputeAlpha(num2, DCutoff);
		double num5 = _prevDerivative + num4 * (num3 - _prevDerivative);
		double cutoffHz = Math.Max(0.01, MinCutoff + Beta * Math.Abs(num5));
		double num6 = ComputeAlpha(num2, cutoffHz);
		double result = (_prevValue += num6 * (value - _prevValue));
		_prevDerivative = num5;
		return result;
	}

	private static double ComputeAlpha(double rateHz, double cutoffHz)
	{
		double num = 1.0 / (Math.PI * 2.0 * Math.Max(0.001, cutoffHz));
		double num2 = 1.0 / Math.Max(1.0, rateHz);
		return 1.0 / (1.0 + num / num2);
	}
}
