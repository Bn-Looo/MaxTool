using System;
using System.Threading;
using System.Threading.Tasks;
namespace MaxTool.App.Bridge;

// Only owns the order and lifetime of host callbacks, not any device or process.
internal sealed class OverlayReleaseEpoch
{
    private readonly object gate = new();
    private Task tail = Task.CompletedTask;
    private long epoch;
    private bool open, pending, ended;
    private void Enqueue(Action callback) =>
        tail = tail.ContinueWith(_ => callback(), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    internal void Request(Action<Func<bool>> action)
    {
        lock (gate)
        {
            if (ended) return;
            if (!open) { open = true; ++epoch; }
            if (pending) return;
            pending = true; long ticket = epoch;
            bool Current() { lock (gate) return open && epoch == ticket; }
            Enqueue(() => {
                try { if (Current()) action(Current); }
                finally { lock (gate) if (epoch == ticket) pending = false; }
            });
        }
    }
    internal void Close(Action release)
    {
        lock (gate)
        {
            if (!open) return;
            open = false; pending = false; ++epoch;
            // Always enqueue the barrier even when the in-flight callback has not
            // reported a lease yet. Subsequent opens cannot pass this release.
            Enqueue(release);
        }
    }
    internal void End(Action release)
    {
        lock (gate)
        {
            if (ended) return;
            ended = true; open = false; pending = false; ++epoch;
            if (tail.IsCompleted) { release(); return; }
            Enqueue(release);
        }
    }
    internal Task Drain() { lock (gate) return tail; }
}
