namespace MaxTool.Core.Scheduling;

public sealed record CpuAffinityPlan(long ProcessMask, long RenderMask, long AvoidMask, long SelfMask, long LogicMask = 0L);
