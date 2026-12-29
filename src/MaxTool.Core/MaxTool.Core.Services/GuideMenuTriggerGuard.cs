using System;

namespace MaxTool.Core.Services;

public sealed class GuideMenuTriggerGuard
{
	private const long EarlyTriggerToleranceMs = 120L;

	private const long InitialTriggerTickMs = -10000L;

	private readonly object _gate = new object();

	private readonly long _shortPressLimitMs;

	private readonly long _debounceWindowMs;

	private bool _guideDown;

	private long _guideDownAtMs;

	private bool _sawChord;

	private long _lastTriggerAtMs = -10000L;

	public GuideMenuTriggerGuard(long maxShortPressMs = 450L, long debounceMs = 350L)
	{
		_shortPressLimitMs = Math.Clamp(maxShortPressMs, 150L, 1200L);
		_debounceWindowMs = Math.Clamp(debounceMs, 100L, 1500L);
	}

	public bool UpdateGuideState(bool guideDown, bool anyOtherButtonOrTriggerActive, long nowTickMs)
	{
		lock (_gate)
		{
			if (guideDown)
			{
				if (!_guideDown)
				{
					_guideDown = true;
					_guideDownAtMs = nowTickMs;
					_sawChord = anyOtherButtonOrTriggerActive;
				}
				else if (anyOtherButtonOrTriggerActive)
				{
					_sawChord = true;
				}
				return false;
			}
			if (!_guideDown)
			{
				return false;
			}
			_guideDown = false;
			long num = Math.Max(0L, nowTickMs - _guideDownAtMs);
			bool sawChord = _sawChord;
			_sawChord = false;
			if (sawChord || num > _shortPressLimitMs)
			{
				return false;
			}
			if (_lastTriggerAtMs >= _guideDownAtMs - 120)
			{
				return false;
			}
			return TryClaimLocked(nowTickMs);
		}
	}

	public bool TryClaimQamMenuToggle(long nowTickMs)
	{
		lock (_gate)
		{
			return TryClaimLocked(nowTickMs);
		}
	}

	public void Reset()
	{
		lock (_gate)
		{
			_guideDown = false;
			_sawChord = false;
		}
	}

	private bool TryClaimLocked(long nowTickMs)
	{
		if (nowTickMs - _lastTriggerAtMs < _debounceWindowMs)
		{
			return false;
		}
		_lastTriggerAtMs = nowTickMs;
		return true;
	}
}
