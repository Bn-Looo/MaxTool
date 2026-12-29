namespace MaxTool.Core.Services;

public sealed class OskRawFallbackGuard
{
	public const ushort VkControl = 17;

	public const ushort VkLControl = 162;

	public const ushort VkRControl = 163;

	public const ushort VkLWin = 91;

	public const ushort VkRWin = 92;

	public const long DefaultChordWindowMs = 150L;

	public const long DefaultHookRecentTriggerWindowMs = 600L;

	public const long DefaultFallbackCooldownMs = 650L;

	public const long DefaultHookStaleThresholdMs = 400L;

	public const long DefaultWatchdogReinstallCooldownMs = 2500L;

	private readonly object _sync = new object();

	private readonly long _chordSpan;

	private readonly long _hookFreshSpan;

	private readonly long _fallbackGap;

	private readonly long _staleAfter;

	private readonly long _reinstallGap;

	private bool _ctrlDown;

	private long _ctrlStamp;

	private bool _winDown;

	private long _winStamp;

	private bool _fallbackTaken;

	private long _fallbackStamp;

	private bool _reinstallTaken;

	private long _reinstallStamp;

	public OskRawFallbackGuard(long chordSpan = 150L, long hookFreshSpan = 600L, long fallbackGap = 650L, long staleAfter = 400L, long reinstallGap = 2500L)
	{
		_chordSpan = EffectivePositive(chordSpan, 150L);
		_hookFreshSpan = EffectivePositive(hookFreshSpan, 600L);
		_fallbackGap = EffectivePositive(fallbackGap, 650L);
		_staleAfter = EffectivePositive(staleAfter, 400L);
		_reinstallGap = EffectivePositive(reinstallGap, 2500L);
	}

	public bool ProcessRawKeyDown(ushort virtualKey, long stampMs)
	{
		bool flag;
		lock (_sync)
		{
			flag = ((virtualKey == 17 || (uint)(virtualKey - 162) <= 1u) ? true : false);
			if (flag)
			{
				_ctrlDown = true;
				_ctrlStamp = stampMs;
				flag = AcceptChord(stampMs, _winDown, _winStamp);
			}
			else if ((uint)(virtualKey - 91) <= 1u)
			{
				_winDown = true;
				_winStamp = stampMs;
				flag = AcceptChord(stampMs, _ctrlDown, _ctrlStamp);
			}
			else
			{
				flag = false;
			}
		}
		return flag;
	}

	public LeakedOskResolution EvaluateLeakedOskAction(long stampMs, long hookTriggerMs)
	{
		lock (_sync)
		{
			if (hookTriggerMs > 0 && WithinHalfOpen(stampMs - hookTriggerMs, _hookFreshSpan))
			{
				return LeakedOskResolution.DismissLegacyOskOnly;
			}
			if (_fallbackTaken && WithinHalfOpen(stampMs - _fallbackStamp, _fallbackGap))
			{
				return LeakedOskResolution.DismissLegacyOskOnly;
			}
			_fallbackTaken = true;
			_fallbackStamp = stampMs;
			return LeakedOskResolution.DismissLegacyOskAndTriggerTabTip;
		}
	}

	public bool ShouldScheduleWatchdogCheck(long stampMs, long hookHitMs)
	{
		lock (_sync)
		{
			if (!IsHookExpired(stampMs, hookHitMs))
			{
				return false;
			}
			return !_reinstallTaken || !WithinHalfOpen(stampMs - _reinstallStamp, _reinstallGap);
		}
	}

	public bool TryClaimWatchdogReinstall(long stampMs, long hookHitMs, bool uiAccessForeground)
	{
		lock (_sync)
		{
			if (uiAccessForeground || !IsHookExpired(stampMs, hookHitMs))
			{
				return false;
			}
			if (_reinstallTaken && WithinHalfOpen(stampMs - _reinstallStamp, _reinstallGap))
			{
				return false;
			}
			_reinstallTaken = true;
			_reinstallStamp = stampMs;
			return true;
		}
	}

	public void Reset()
	{
		lock (_sync)
		{
			_ctrlDown = false;
			_ctrlStamp = 0L;
			_winDown = false;
			_winStamp = 0L;
			_fallbackTaken = false;
			_fallbackStamp = 0L;
			_reinstallTaken = false;
			_reinstallStamp = 0L;
		}
	}

	private bool AcceptChord(long stampMs, bool otherDown, long otherStamp)
	{
		if (!otherDown || !WithinClosed(stampMs - otherStamp, _chordSpan))
		{
			return false;
		}
		_ctrlDown = false;
		_winDown = false;
		return true;
	}

	private bool IsHookExpired(long stampMs, long hitMs)
	{
		if (hitMs > 0)
		{
			return stampMs - hitMs > _staleAfter;
		}
		return true;
	}

	private static bool WithinClosed(long deltaTicks, long limitMs)
	{
		if (deltaTicks >= 0)
		{
			return deltaTicks <= limitMs;
		}
		return false;
	}

	private static bool WithinHalfOpen(long deltaTicks, long limitMs)
	{
		if (deltaTicks >= 0)
		{
			return deltaTicks < limitMs;
		}
		return false;
	}

	private static long EffectivePositive(long candidate, long defaultValue)
	{
		if (candidate <= 0)
		{
			return defaultValue;
		}
		return candidate;
	}
}
