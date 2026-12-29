using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace MaxTool.Core.Services;

public static class SleepRetryInputGuard
{
	public static async Task<bool> WaitWithoutNewInputAsync(TimeSpan duration, uint? armedAtInput, Func<uint?> lastInput, CancellationToken token)
	{
		if (!armedAtInput.HasValue)
		{
			return false;
		}
		Stopwatch start = Stopwatch.StartNew();
		while (true)
		{
			token.ThrowIfCancellationRequested();
			if (lastInput() != armedAtInput)
			{
				return false;
			}
			TimeSpan timeSpan = duration - start.Elapsed;
			if (timeSpan <= TimeSpan.Zero)
			{
				break;
			}
			await Task.Delay((timeSpan < TimeSpan.FromMilliseconds(200.0)) ? timeSpan : TimeSpan.FromMilliseconds(200.0), token).ConfigureAwait(continueOnCapturedContext: false);
		}
		return true;
	}
}
