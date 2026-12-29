using System;

namespace MaxTool.Core.Scheduling;

public sealed class CpuAffinityRequest
{
	public string AffinityRevision { get; init; } = "";


	public string Action { get; init; } = "";


	public int[] Cpus { get; init; } = Array.Empty<int>();


	public int? ThreadId { get; init; }

	public string? ThreadStarted { get; init; }

	public int[] ReservedCoreIndices { get; init; } = Array.Empty<int>();


	public bool Persist { get; init; }

	public string? Field { get; init; }
}
