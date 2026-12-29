using System;

namespace MaxTool.Core.Services;

public sealed class PowerTransitionGate
{
	private readonly object _gate = new object();

	private bool _suspended;

	private DateTime? _lastResumeUtc;

	public bool TrySuspend()
	{
		lock (_gate)
		{
			if (_suspended)
			{
				return false;
			}
			_suspended = true;
			return true;
		}
	}

	public bool TryResume(DateTime nowUtc, DateTime? observedGapStart = null, bool requireSuspend = false)
	{
		lock (_gate)
		{
			if (requireSuspend && !_suspended)
			{
				return false;
			}
			if (!_suspended)
			{
				DateTime? lastResumeUtc = _lastResumeUtc;
				if (lastResumeUtc.HasValue)
				{
					DateTime valueOrDefault = lastResumeUtc.GetValueOrDefault();
					if (!observedGapStart.HasValue || observedGapStart.Value <= valueOrDefault || nowUtc <= observedGapStart.Value)
					{
						return false;
					}
				}
			}
			_suspended = false;
			_lastResumeUtc = nowUtc;
			return true;
		}
	}
}
