using System;
using System.Collections.Generic;

namespace MaxTool.Core.Scheduling;

public sealed class CpuApplyState
{
	public string GameId { get; init; } = "";


	public int Pid { get; init; }

	public long ConfigRevision { get; init; }

	public bool Applied { get; init; }

	public string Message { get; init; } = "";


	public List<int> AppliedCpus { get; init; } = new List<int>();


	public string PriorityClass { get; init; } = "";


	public string CorePolicy { get; init; } = "hard";


	public List<int> RenderThreadIds { get; init; } = new List<int>();


	public List<int> LogicThreadIds { get; init; } = new List<int>();


	public List<int> PinnedCoreIndices { get; init; } = new List<int>();


	public List<int> LogicCoreIndices { get; init; } = new List<int>();


	public double RenderThreadShare { get; init; }

	public int AvoidedThreads { get; init; }

	public bool IsolationApplied { get; init; }

	public DateTimeOffset AtUtc { get; init; } = DateTimeOffset.UtcNow;

}
