namespace MaxTool.Core.Scheduling;

public sealed record CpuAffinityResponse(bool Ok, bool Changed, string ReasonCode, string Message, CpuAffinitySnapshot Snapshot);
