namespace MaxTool.Core.Scheduling;

public sealed record CpuThreadAffinityState(int Id, string Started, int[] HardCpus, bool CanSet);
