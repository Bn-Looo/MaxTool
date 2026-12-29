using System;
using System.Threading;

namespace MaxTool.App;

internal static class QamDialogGuard
{
	private sealed class GuardLease : IDisposable
	{
		private int _disposed;

		public void Dispose()
		{
			if (Interlocked.Exchange(ref _disposed, 1) == 0)
			{
				Volatile.Write(ref _graceUntilTick64, Environment.TickCount64 + 350);
				Interlocked.Decrement(ref _activeCount);
			}
		}
	}

	private static int _activeCount;

	private static long _graceUntilTick64;

	public static bool IsActive
	{
		get
		{
			if (Volatile.Read(ref _activeCount) <= 0)
			{
				return Environment.TickCount64 < Volatile.Read(ref _graceUntilTick64);
			}
			return true;
		}
	}

	public static IDisposable BeginScope()
	{
		Interlocked.Increment(ref _activeCount);
		return new GuardLease();
	}
}
