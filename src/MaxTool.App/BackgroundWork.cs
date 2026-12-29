using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace MaxTool.App;

internal static class BackgroundWork
{
    // The caller deliberately does not wait for UI refresh / startup work.
    // Observe failures without blocking the dispatcher or changing cancellation.
    internal static void Observe(Task task, [System.Runtime.CompilerServices.CallerMemberName] string caller = "")
    {
        _ = task.ContinueWith(failed =>
        {
            Exception? cause = failed.Exception?.GetBaseException();
            Trace.TraceError("MaxTool {0}: background operation failed ({1})", caller, cause?.GetType().Name);
        }, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
    }
}
