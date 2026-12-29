using System;
using System.Threading;

namespace MaxTool.App.Services;

internal sealed class GovernanceWriteEpoch
{
	internal readonly struct Ticket
	{
		private readonly GovernanceWriteEpoch _owner;

		private readonly long _id;

		internal bool IsCurrent
		{
			get
			{
				if (_owner != null)
				{
					return Interlocked.Read(ref _owner._epoch) == _id;
				}
				return false;
			}
		}

		internal Ticket(GovernanceWriteEpoch owner, long id)
		{
			_owner = owner;
			_id = id;
		}

		internal bool TrySubmit(Func<bool> writer, out bool applied)
		{
			applied = false;
			if (_owner == null)
			{
				return false;
			}
			lock (_owner._commit)
			{
				if (!IsCurrent)
				{
					return false;
				}
				applied = writer();
				return true;
			}
		}
	}

	private readonly object _commit = new object();

	private long _epoch;

	internal Ticket Capture()
	{
		return new Ticket(this, Interlocked.Read(ref _epoch));
	}

	internal void Invalidate()
	{
		lock (_commit)
		{
			Interlocked.Increment(ref _epoch);
		}
	}
}
