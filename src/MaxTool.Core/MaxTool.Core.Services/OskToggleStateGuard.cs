using System;
using System.Threading;

namespace MaxTool.Core.Services;

public sealed class OskToggleStateGuard
{
	private int _visibility;

	private int _closePending;

	private long _visibleStamp;

	private long _closeStamp;

	private long _refreshBlockUntil;

	public bool CachedVisible => Volatile.Read(ref _visibility) == 1;

	private bool IsClosePending => Volatile.Read(ref _closePending) != 0;

	public void RecordSample(bool isVisible, long nowTicks)
	{
		if (!isVisible)
		{
			Volatile.Write(ref _visibility, 0);
		}
		else if (Volatile.Read(ref _closePending) == 0 && nowTicks >= Interlocked.Read(ref _refreshBlockUntil))
		{
			Volatile.Write(ref _visibility, 1);
			Interlocked.Exchange(ref _visibleStamp, nowTicks);
		}
	}

	public bool ShouldCloseFromSnapshot(long nowTicks, int autoDismissGraceMs = 550)
	{
		if (!IsClosePending && !CachedVisible)
		{
			return WithinAutoDismissGrace(nowTicks, autoDismissGraceMs);
		}
		return true;
	}

	public bool ShouldCloseWithLiveQuery(bool liveVisible, long nowTicks, int autoDismissGraceMs = 750)
	{
		RecordSample(liveVisible, nowTicks);
		if (!liveVisible && !IsClosePending)
		{
			return WithinAutoDismissGrace(nowTicks, autoDismissGraceMs);
		}
		return true;
	}

	public void BeginIntentionalClose(long nowTicks)
	{
		Volatile.Write(ref _closePending, 1);
		Interlocked.Exchange(ref _closeStamp, nowTicks);
		Interlocked.Exchange(ref _visibleStamp, 0L);
		Volatile.Write(ref _visibility, 0);
	}

	public void CompleteIntentionalClose(long nowTicks, int postCloseSuppressMs = 350)
	{
		Interlocked.Exchange(ref _closeStamp, nowTicks);
		Interlocked.Exchange(ref _refreshBlockUntil, nowTicks + Math.Max(0, postCloseSuppressMs));
		Interlocked.Exchange(ref _visibleStamp, 0L);
		Volatile.Write(ref _visibility, 0);
		Volatile.Write(ref _closePending, 0);
	}

	public void BeginIntentionalOpen()
	{
		Interlocked.Exchange(ref _refreshBlockUntil, 0L);
		Volatile.Write(ref _closePending, 0);
	}

	private bool WithinAutoDismissGrace(long nowTicks, int graceMs)
	{
		long num = Interlocked.Read(ref _visibleStamp);
		long num2 = Interlocked.Read(ref _closeStamp);
		if (num <= 0 || num <= num2)
		{
			return false;
		}
		long num3 = nowTicks - num;
		if (num3 >= 0)
		{
			return num3 < graceMs;
		}
		return false;
	}
}
