using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace MaxTool.Core.Services;

public static class BoundedProcessOutput
{
	public static (bool Completed, string StdOut, string StdErr) Read(System.Diagnostics.Process process, int timeoutMs)
	{
		using var deadline = new CancellationTokenSource(timeoutMs);
		var ct = deadline.Token;
		var stdout = process.StandardOutput.ReadToEndAsync(ct);
		var stderr = process.StandardError.ReadToEndAsync(ct);
		var exit = process.WaitForExitAsync(ct);
		try
		{
			Task.WhenAll(stdout, stderr, exit).WaitAsync(ct).GetAwaiter().GetResult();
			return (true, stdout.GetAwaiter().GetResult(), stderr.GetAwaiter().GetResult());
		}
		catch (OperationCanceledException)
		{
			// Only this caller-owned process. Never kill by name or wait indefinitely after cancellation.
			try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
			return (false, "", "timeout; result not confirmed");
		}
		finally
		{
			if (!deadline.IsCancellationRequested) deadline.Cancel();
		}
	}
}
