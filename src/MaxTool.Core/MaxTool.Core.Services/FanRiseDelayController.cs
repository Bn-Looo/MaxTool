using System;

namespace MaxTool.Core.Services;

public sealed class FanRiseDelayController
{
	public const int MinDelaySeconds = 0;

	public const int MaxDelaySeconds = 20;

	private DateTime _riseStartUtc = DateTime.MinValue;

	private int _riseStartPct = -1;

	private int _riseTargetPct = -1;

	private int _rampDir;

	public static int ClampDelaySeconds(int seconds)
	{
		return Math.Clamp(seconds, 0, 20);
	}

	public static double ResolveFallDurationSeconds(int delaySeconds)
	{
		int d = ClampDelaySeconds(delaySeconds);
		if (d <= 0)
		{
			return 0.0;
		}
		return Math.Min(30.0, Math.Max((double)d * 1.5, (double)d + 1.0));
	}

	public void Reset()
	{
		_riseStartUtc = DateTime.MinValue;
		_riseStartPct = -1;
		_riseTargetPct = -1;
		_rampDir = 0;
	}

	public int Evaluate(DateTime nowUtc, int currentWrittenPct, int targetPct, int tempC, int riseDelaySeconds, bool forceImmediate = false)
	{
		int num = ClampDelaySeconds(riseDelaySeconds);
		if (forceImmediate || num <= 0 || currentWrittenPct < 0 || targetPct == currentWrittenPct || tempC >= 100)
		{
			Reset();
			return targetPct;
		}
		int dir = ((targetPct > currentWrittenPct) ? 1 : (-1));
		if (_riseStartUtc == DateTime.MinValue || _riseStartPct < 0 || _rampDir != dir)
		{
			_riseStartUtc = nowUtc;
			_riseStartPct = currentWrittenPct;
			_riseTargetPct = targetPct;
			_rampDir = dir;
		}
		else if (targetPct != _riseTargetPct)
		{
			_riseTargetPct = targetPct;
		}
		double duration = ((dir > 0) ? (double)num : ResolveFallDurationSeconds(num));
		double num2 = Math.Max(0.0, (nowUtc - _riseStartUtc).TotalSeconds);
		if (num2 >= duration)
		{
			Reset();
			return targetPct;
		}
		double num3 = num2 / duration;
		int computed = (int)Math.Round((double)_riseStartPct + (double)(_riseTargetPct - _riseStartPct) * num3);
		return (dir > 0)
			? Math.Clamp(computed, currentWrittenPct, targetPct)
			: Math.Clamp(computed, targetPct, currentWrittenPct);
	}
}
