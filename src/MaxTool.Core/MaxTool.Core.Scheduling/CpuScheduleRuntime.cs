using System;
using MaxTool.Core.Models;

namespace MaxTool.Core.Scheduling;

public static class CpuScheduleRuntime
{
	public static Func<string, GameEntry?>? GameResolver { get; set; }

	public static GameEntry? FindGame(string gameId)
	{
		return GameResolver?.Invoke(gameId);
	}
}
