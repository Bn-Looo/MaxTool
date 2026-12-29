using System;

namespace MaxTool.Core.Scheduling;

public sealed record CpuAffinitySnapshot
{
	public string GameId { get; init; } = "";


	public int Pid { get; init; }

	public string ProcessStarted { get; init; } = "";


	public string TopologyRevision { get; init; } = "";


	public long ConfigRevision { get; init; }

	public long MembershipRevision { get; init; }

	public string AffinityRevision { get; init; } = "";


	public bool CanSetProcessHard { get; init; }

	public bool CanSetProcessSoft { get; init; }

	public bool CanSetThreadHard { get; init; }

	public bool CanSetWholeCore { get; init; }

	public int[] ProcessHardCpus { get; init; } = Array.Empty<int>();


	public int[] ProcessSoftCpus { get; init; } = Array.Empty<int>();


	public int[] AvailableCpus { get; init; } = Array.Empty<int>();


	public int[] SystemHardCpus { get; init; } = Array.Empty<int>();


	public CpuThreadAffinityState[] Threads { get; init; } = Array.Empty<CpuThreadAffinityState>();


	public bool ThreadListTruncated { get; init; }

	public int[] PreservedCoreIndices { get; init; } = Array.Empty<int>();


	public int[] AvoidedCoreIndices { get; init; } = Array.Empty<int>();


	public string[] OriginalFields { get; init; } = Array.Empty<string>();


	public string ReasonCode { get; init; } = "ok";


	public string Message { get; init; } = "";

}
