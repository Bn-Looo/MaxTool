using System;

namespace MaxTool.App.Native;

internal sealed class OverlayOutputIsolation
{
	private sealed class Phase
	{
		internal readonly long Id;

		internal readonly long ReleasedAt;

		internal readonly bool Muted;

		internal readonly ushort[] Held;

		public Phase(long id, bool muted, ushort buttons, long releasedAt)
		{
			Id = id;
			ReleasedAt = releasedAt;
			Muted = muted;
			Held = new ushort[3] { buttons, buttons, buttons };
		}
	}

	private readonly object _transition = new object();

	private readonly object[] _streamLocks = new object[3]
	{
		new object(),
		new object(),
		new object()
	};

	private volatile Phase _phase = new Phase(0L, muted: false, 0, -1L);

	internal long Ticket => _phase.Id;

	internal object StreamLock(OverlayOutputChannel channel)
	{
		return _streamLocks[(int)channel];
	}

	internal void SetMuted(bool muted, Func<ushort?> readButtons)
	{
		lock (_transition)
		{
			Phase phase = _phase;
			if (phase.Muted != muted)
			{
				ushort buttons = (ushort)((!muted) ? ((ushort)(readButtons().GetValueOrDefault(ushort.MaxValue) & 0xF7FFu)) : 0);
				_phase = new Phase(phase.Id + 1, muted, buttons, muted ? (-1) : Environment.TickCount64);
			}
		}
	}

	internal bool Neutralize(long ticket)
	{
		Phase phase = _phase;
		if (!phase.Muted)
		{
			return ticket != phase.Id;
		}
		return true;
	}

	internal bool Admit(long ticket)
	{
		lock (_transition)
		{
			return _phase.Id == ticket;
		}
	}

	internal bool Filter(long ticket, OverlayOutputChannel channel, bool valid, ref XInputGamepad pad, long observedAt = long.MaxValue)
	{
		Phase phase = _phase;
		if (phase.Muted || phase.Id != ticket || !valid || observedAt <= phase.ReleasedAt)
		{
			pad = default(XInputGamepad);
			return false;
		}
		ref ushort reference = ref phase.Held[(int)channel];
		reference &= pad.wButtons;
		pad.wButtons &= (ushort)(~reference);
		return true;
	}

	internal static bool AvoidFocus(ExclusiveState state, bool previousCoversMonitor, bool isolate, bool gameOrMonitor)
	{
		if (state == ExclusiveState.Exclusive || previousCoversMonitor)
		{
			return true;
		}
		return !isolate && gameOrMonitor;
	}
}
