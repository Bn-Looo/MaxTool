using System;
namespace MaxTool.App.Bridge;

// Display evidence is maintained exclusively by observed display events.
// Ownership of temporary manual preparation is separate, so an OS refusal can
// never invent a dark screen or resume a later, independently observed suspend.
internal sealed class SleepRequestOwnership
{
    private readonly object gate = new();
    private long epoch, manualTicket;
    private DateTime? offSince;
    internal DateTime? OffSince { get { lock (gate) return offSince; } }
    internal void ObserveDisplay(bool on, DateTime utc)
    { lock (gate) { if (on) offSince = null; else offSince ??= utc; } }
    internal long Prepare(bool manual, Func<bool> trySuspend)
    {
        lock (gate)
        {
            if (!manual) { ++epoch; manualTicket = 0; }
            if (!trySuspend()) return 0;
            long t = ++epoch;
            manualTicket = manual ? t : 0;
            return t;
        }
    }
    internal bool Resume(Func<bool> tryResume)
    {
        lock (gate)
        {
            if (!tryResume()) return false;
            ++epoch; manualTicket = 0;
            return true;
        }
    }
    internal bool Reject(long t, Func<bool> rollback)
    {
        lock (gate)
        {
            if (t == 0 || manualTicket != t || epoch != t) return false;
            manualTicket = 0; ++epoch;
            return rollback();
        }
    }
}
